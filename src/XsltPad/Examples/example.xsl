<?xml version="1.0" encoding="UTF-8"?>
<xsl:stylesheet version="2.0"
    xmlns:xsl="http://www.w3.org/1999/XSL/Transform"
    xmlns:xs="http://www.w3.org/2001/XMLSchema"
    exclude-result-prefixes="xs">

  <xsl:output method="xml" indent="yes"/>

  <!-- Groups the books by genre (for-each-group is new in XSLT 2.0). -->
  <xsl:template match="/library">
    <genres>
      <xsl:for-each-group select="book" group-by="@genre">
        <xsl:sort select="current-grouping-key()"/>
        <genre name="{current-grouping-key()}" books="{count(current-group())}">
          <total>
            <xsl:value-of select="format-number(sum(current-group()/xs:decimal(price)), '0.00')"/>
          </total>
          <xsl:apply-templates select="current-group()"/>
        </genre>
      </xsl:for-each-group>
    </genres>
  </xsl:template>

  <xsl:template match="book">
    <title><xsl:value-of select="title"/></title>
  </xsl:template>

</xsl:stylesheet>
